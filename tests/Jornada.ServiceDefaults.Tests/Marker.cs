using System.Globalization;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// Synthetic personal data planted in the places where a framework or a library could copy it (a route, a query string, a header, a
/// raw request, an exception message), and the texts a sink must never contain. Fake data only: the coordinates are a public
/// landmark, the e-mail uses a reserved domain, the CURP has a fake name part.
/// </summary>
internal sealed class Marker
{
    private Marker(Guid workerId) => WorkerId = workerId;

    public const string Email = "round2.marker@ejemplo.test";
    public const string Curp = "RTWO800101HDFXYZ09";
    public const double Latitude = 19.432608;
    public const double Longitude = -99.133209;

    /// <summary>A worker identifier: it is personal data in a route (the concrete URL names the person).</summary>
    public Guid WorkerId { get; }

    public static Marker New() => new(Guid.NewGuid());

    /// <summary>"lat,lon" as it would be copied into a text.</summary>
    public static string Coordinates => string.Create(CultureInfo.InvariantCulture, $"{Latitude},{Longitude}");

    /// <summary>Every spelling of every marker a sink must not contain (searched ignoring case).</summary>
    public IReadOnlyList<string> Forbidden =>
    [
        Email, "round2.marker", Uri.EscapeDataString(Email),
        Curp,
        WorkerId.ToString("D"), WorkerId.ToString("N"),
        "19.432608", "99.133209",
    ];
}
