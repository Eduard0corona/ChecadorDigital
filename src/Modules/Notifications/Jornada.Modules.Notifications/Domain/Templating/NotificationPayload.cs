using System.Text.Json;
using NodaTime.Text;

namespace Jornada.Modules.Notifications.Domain.Templating;

/// <summary>Why the values of a notification could not be read for its in-app template; an enumeration, so a log can never carry a value (SEC-047).</summary>
internal enum PayloadProblem
{
    /// <summary>The payload is not a JSON object.</summary>
    NotAnObject,

    /// <summary>A variable the in-app template inserts has no value.</summary>
    MissingValue,

    /// <summary>A value has the wrong JSON type or breaks the rule of its variable (<see cref="TemplateValues"/>).</summary>
    WrongValue,
}

/// <summary>
/// Reads the <c>PayloadJson</c> of a notification (06 ENT-Notification) into the <see cref="TemplateValues"/> of its in-app template: the format that every
/// writer of a notification follows (BLK-F1-021 part 21e) and that the in-app center reads (part 21c).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-021 part 21c; 21b left the shape of each value to the first reader or writer): a JSON object with one member per variable, by its
/// name, holding the <b>raw</b> value, never the written one, so the template of the version of the notification writes it (<c>PA-021-10</c>):
/// </para>
/// <list type="bullet">
/// <item><see cref="VariableKind.Text"/>: a JSON string.</item>
/// <item><see cref="VariableKind.Date"/>: a JSON string <c>YYYY-MM-DD</c> (07 §1.5), the date already in the zone that gives it meaning; written "mié 12/11".</item>
/// <item><see cref="VariableKind.Count"/>: a JSON integer, 0 or more.</item>
/// <item><see cref="VariableKind.Choice"/>: the key, a JSON string (<c>ClockOut</c>); written as its label.</item>
/// <item><see cref="VariableKind.Url"/>: an absolute https URL, a JSON string.</item>
/// </list>
/// <para>
/// Only the variables the in-app template inserts are read; any other member (the <c>enlace</c> of an e-mail, a value of a later version) is ignored. Each
/// value goes through the same checks as when it is set (<see cref="TemplateValues"/>), so a payload no writer of the domain would write is not read. Nothing
/// here writes a value anywhere but into the values it returns: the payload is <b>DP</b> (06) and never reaches a log.
/// </para>
/// </remarks>
internal static class NotificationPayload
{
    /// <summary>The deepest nesting read: the format is one flat object, so anything deeper is not a payload of this format.</summary>
    private const int MaxDepth = 4;

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = MaxDepth, AllowDuplicateProperties = false };

    /// <summary>Reads the values of the in-app template of <paramref name="definition"/> from <paramref name="payloadJson"/>.</summary>
    /// <param name="definition">The event, and version of its template, that the notification names (<c>TitleKey</c>).</param>
    /// <param name="payloadJson">The <c>PayloadJson</c> of the notification.</param>
    /// <param name="values">The values, set for every variable the in-app template inserts; null when the payload cannot be read.</param>
    /// <param name="problem">Why it cannot be read; null when it can.</param>
    /// <returns>Whether every variable the in-app template inserts has a valid value.</returns>
    public static bool TryRead(NotificationEventDefinition definition, string payloadJson, out TemplateValues? values, out PayloadProblem? problem)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(payloadJson);
        values = null;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(payloadJson, Options);
        }
        catch (JsonException)
        {
            problem = PayloadProblem.NotAnObject;
            return false;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                problem = PayloadProblem.NotAnObject;
                return false;
            }

            var read = definition.NewValues();
            var inApp = definition.TemplateFor(NotificationChannel.InApp)
                ?? throw new InvalidOperationException($"{definition.Code} has no in-app template, and every event of the catalog has one.");
            foreach (var name in inApp.VariableNames)
            {
                if (!document.RootElement.TryGetProperty(name, out var element))
                {
                    problem = PayloadProblem.MissingValue;
                    return false;
                }

                var variable = definition.Variables.Single(variable => variable.Name == name);
                if (!TrySet(read, variable, element))
                {
                    problem = PayloadProblem.WrongValue;
                    return false;
                }
            }

            values = read;
            problem = null;
            return true;
        }
    }

    private static bool TrySet(TemplateValues values, TemplateVariable variable, JsonElement element)
    {
        try
        {
            switch (variable.Kind)
            {
                case VariableKind.Text when element.ValueKind == JsonValueKind.String:
                    values.Text(variable.Name, element.GetString()!);
                    return true;
                case VariableKind.Date when element.ValueKind == JsonValueKind.String
                    && LocalDatePattern.Iso.Parse(element.GetString()!) is { Success: true } date:
                    values.Date(variable.Name, date.Value);
                    return true;
                case VariableKind.Count when element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var count):
                    values.Count(variable.Name, count);
                    return true;
                case VariableKind.Choice when element.ValueKind == JsonValueKind.String:
                    values.Choice(variable.Name, element.GetString()!);
                    return true;
                case VariableKind.Url when element.ValueKind == JsonValueKind.String
                    && Uri.TryCreate(element.GetString(), UriKind.Absolute, out var url):
                    values.Url(variable.Name, url);
                    return true;
                default:
                    return false;
            }
        }
        catch (ArgumentException)
        {
            // The value breaks the rule of its variable (a negative count, a key that is not a choice, a line break in a text): not read, and not logged.
            return false;
        }
    }
}
