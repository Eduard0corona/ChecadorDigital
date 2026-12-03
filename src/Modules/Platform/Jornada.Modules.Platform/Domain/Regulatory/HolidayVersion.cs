using Jornada.Modules.Platform.Contracts.Regulatory;
using NodaTime;

namespace Jornada.Modules.Platform.Domain.Regulatory;

/// <summary>A day of mandatory rest of a published set, with the instant its set was published.</summary>
/// <param name="Holiday">The day.</param>
/// <param name="SetCode">The code of its set.</param>
/// <param name="PublishedAt">When its set was published: for a year, a key and a state, the days of the set published later replace the others.</param>
internal sealed record HolidayVersion(StatutoryHoliday Holiday, string SetCode, Instant PublishedAt);
