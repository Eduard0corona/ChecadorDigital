using OpenIddict.Abstractions;

namespace Jornada.Identity.Oidc;

/// <summary>
/// Prunes the token and authorization stores of OpenIddict every hour: entries that are no longer valid (expired, redeemed, revoked) and older than
/// <see cref="MinimumAge"/>. 14 days is the lifetime of a refresh token: a redeemed refresh token stays in the store as long as it could be replayed, so
/// its reuse is still detected and revokes its family (SEC-026) instead of being merely unknown.
/// </summary>
internal sealed partial class OidcTokenPruning(IServiceScopeFactory scopes, TimeProvider timeProvider, ILogger<OidcTokenPruning> logger) : BackgroundService
{
    /// <summary>How often the stores are pruned.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    /// <summary>The minimum age of a pruned entry: the default lifetime of the refresh tokens of OpenIddict (14 days).</summary>
    public static readonly TimeSpan MinimumAge = TimeSpan.FromDays(14);

    /// <summary>Prunes once.</summary>
    /// <returns>The tokens and the authorizations removed.</returns>
    public async Task<(long Tokens, long Authorizations)> PruneOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var threshold = timeProvider.GetUtcNow() - MinimumAge;
        var tokens = await scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>().PruneAsync(threshold, cancellationToken).ConfigureAwait(false);
        var authorizations = await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>().PruneAsync(threshold, cancellationToken).ConfigureAwait(false);
        LogPruned(tokens, authorizations);
        return (tokens, authorizations);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await PruneOnceAsync(stoppingToken).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // The pruning survives a failure of the database and tries again on the next tick.
                catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
#pragma warning restore CA1031
                {
                    LogPruneFailed(exception);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    [LoggerMessage(EventId = 4202, Level = LogLevel.Information, Message = "The OpenIddict stores were pruned: {Tokens} tokens and {Authorizations} authorizations.")]
    private partial void LogPruned(long tokens, long authorizations);

    [LoggerMessage(EventId = 4203, Level = LogLevel.Error, Message = "The OpenIddict stores could not be pruned; the pruning tries again on the next tick.")]
    private partial void LogPruneFailed(Exception exception);
}
