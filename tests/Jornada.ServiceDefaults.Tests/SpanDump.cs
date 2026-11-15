using System.Diagnostics;
using System.Globalization;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>Every string an exporter can read out of a span: name, tags, status description, baggage, events, their tags and links.</summary>
internal static class SpanDump
{
    /// <summary>The name an exporter puts on the span. The only place of the tests that reads <see cref="Activity.DisplayName"/> (banned, see BannedSymbols.txt).</summary>
    public static string NameOf(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

#pragma warning disable RS0030 // Reading the name is what the tests assert on; production code never needs to.
        return activity.DisplayName;
#pragma warning restore RS0030
    }

    public static string Of(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

        var parts = new List<string> { NameOf(activity), activity.OperationName, activity.StatusDescription ?? string.Empty };
        parts.AddRange(activity.TagObjects.SelectMany(tag => new[] { tag.Key, Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? string.Empty }));
        parts.AddRange(activity.Baggage.SelectMany(item => new[] { item.Key, item.Value ?? string.Empty }));
        foreach (var activityEvent in activity.Events)
        {
            parts.Add(activityEvent.Name);
            parts.AddRange(activityEvent.Tags.SelectMany(tag => new[] { tag.Key, Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? string.Empty }));
        }

        foreach (var link in activity.Links)
        {
            parts.AddRange((link.Tags ?? []).SelectMany(tag => new[] { tag.Key, Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? string.Empty }));
        }

        return string.Join('\n', parts);
    }
}
