using NodaTime;

namespace Jornada.SharedKernel;

/// <summary>
/// NodaTime <see cref="IClock"/> over <see cref="TimeProvider"/> (ADR-015, 05 §12): one single source of time in the whole
/// process, so a <c>FakeTimeProvider</c> in tests moves the domain clock too. It is the only place that reads the time.
/// </summary>
/// <param name="timeProvider">The clock to adapt.</param>
public sealed class TimeProviderClock(TimeProvider timeProvider) : IClock
{
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    /// <inheritdoc />
    public Instant GetCurrentInstant() => Instant.FromDateTimeOffset(_timeProvider.GetUtcNow());
}
