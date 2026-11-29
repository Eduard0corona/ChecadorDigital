namespace Jornada.Infrastructure.Outbox;

/// <summary>The knobs of the <see cref="OutboxDispatcher"/> (05 §9.1); the defaults are the values of the spec.</summary>
public sealed class OutboxDispatcherOptions
{
    /// <summary>Messages claimed per batch (05 §9.1: 200).</summary>
    public int BatchSize { get; set; } = 200;

    /// <summary>Attempts before a message becomes poison and raises the alert (05 §9.1: 10).</summary>
    public int MaxAttempts { get; set; } = 10;

    /// <summary>Wait between batches while there is work (05 §9.1: 200 ms).</summary>
    public TimeSpan BusyDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Wait between batches while the outbox is empty (05 §9.1: 2 s).</summary>
    public TimeSpan IdleDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The first retry delay; each further attempt doubles it, up to <see cref="MaxRetryDelay"/>.</summary>
    public TimeSpan FirstRetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest retry delay.</summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>The delay before the attempt that follows failed attempt number <paramref name="failedAttempts"/> (1 for the first failure).</summary>
    internal TimeSpan RetryDelay(int failedAttempts)
    {
        var factor = Math.Pow(2, Math.Clamp(failedAttempts - 1, 0, 30));
        var delay = TimeSpan.FromMilliseconds(FirstRetryDelay.TotalMilliseconds * factor);
        return delay < MaxRetryDelay ? delay : MaxRetryDelay;
    }
}
