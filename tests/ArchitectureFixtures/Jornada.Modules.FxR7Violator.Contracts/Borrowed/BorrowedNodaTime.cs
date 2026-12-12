// Types of our own in the namespace of NodaTime: nothing prevents a project from declaring them, and a name is not an origin (MINOR of #128). Internal,
// so that the architecture tests, which reference every fixture, still see a single NodaTime.LocalDate and a single NodaTime.Instant.
namespace NodaTime;

/// <summary>A "date" declared by this project as <c>NodaTime.LocalDate</c>. It holds a CURP, so an event that carries it carries the CURP.</summary>
/// <param name="Curp">Personal data.</param>
internal sealed record LocalDate(string Curp);

/// <summary>An "instant" declared by this project as <c>NodaTime.Instant</c>, with a name inside.</summary>
/// <param name="Who">Personal data.</param>
internal sealed record Instant(string Who);
