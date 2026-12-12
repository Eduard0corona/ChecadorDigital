using System.Globalization;
using System.Text.Json;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Scheduling.Contracts.Workdays;

/// <summary>
/// The night window of art. 60 (RN-045; the parameter <c>shift_window.night</c> of the catalog, level F): a minute is night when its local hour is in
/// <c>[From, To)</c>, across midnight when <see cref="To"/> is not after <see cref="From"/> (20:00 to 06:00). It comes from the catalog in force on the
/// date, never from a constant (invariant 7).
/// </summary>
public sealed record NightWindow
{
    private static readonly LocalTimePattern Hour = LocalTimePattern.Create("HH':'mm", CultureInfo.InvariantCulture);

    /// <summary>A window from <paramref name="from"/> (inclusive) to <paramref name="to"/> (exclusive).</summary>
    /// <exception cref="ArgumentException">The two hours are the same: the window would be empty or the whole day.</exception>
    public NightWindow(LocalTime from, LocalTime to)
    {
        if (from == to)
        {
            throw new ArgumentException("The night window goes between two different hours.", nameof(to));
        }

        From = from;
        To = to;
    }

    /// <summary>The first local hour of the window.</summary>
    public LocalTime From { get; }

    /// <summary>The local hour where the window ends (not included).</summary>
    public LocalTime To { get; }

    /// <summary>Whether a local hour is night.</summary>
    public bool Contains(LocalTime time) => From < To ? time >= From && time < To : time >= From || time < To;

    /// <summary>The window of the value of <c>shift_window.night</c>: <c>{"from":"20:00","to":"06:00"}</c>.</summary>
    /// <exception cref="FormatException">The value is not an object with <c>from</c> and <c>to</c> as <c>HH:mm</c>.</exception>
    public static NightWindow FromParameter(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object
            || !value.TryGetProperty("from", out var from) || from.ValueKind != JsonValueKind.String
            || !value.TryGetProperty("to", out var to) || to.ValueKind != JsonValueKind.String
            || Hour.Parse(from.GetString()!) is not { Success: true } start
            || Hour.Parse(to.GetString()!) is not { Success: true } end
            || start.Value == end.Value)
        {
            throw new FormatException("The night window is {\"from\":\"HH:mm\",\"to\":\"HH:mm\"} with two different hours.");
        }

        return new NightWindow(start.Value, end.Value);
    }
}
