using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Features;
using Jornada.Modules.Platform.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Platform.Features;

/// <summary>
/// <see cref="IApprovalsCutover"/> over <c>plat.FeatureFlag</c>, with the context of the scope (it joins the transaction of the delivery that reads it).
/// </summary>
/// <remarks>
/// No cache (<c>SUPUESTO</c> 219 of the note of BLK-F2-004): a point read by the unique index, only when <c>Approvals:FreezeRoutes</c> is on and a flow is
/// opened, so the opening sees the mark as soon as the deployment registers it, or removes it, and never a value of another instance.
/// </remarks>
/// <param name="context">The context of the scope.</param>
/// <param name="timeProvider">The clock: a mark after now is not a mark yet.</param>
internal sealed class ApprovalsCutover(PlatformDbContext context, TimeProvider timeProvider) : IApprovalsCutover
{
    /// <summary>The key of the global row (06 ENT-ApprovalRoute, «Corte de 19h a 4i»).</summary>
    public const string Key = "Approvals.v2_cutover_completed";

    /// <summary>The scope of the row: the platform, not a tenant.</summary>
    public const string GlobalScope = "Global";

    public async Task<Instant?> CompletedAtAsync(CancellationToken cancellationToken)
    {
        var row = await context.FeatureFlags
            .AsNoTracking()
            .Where(static flag => flag.Key == Key && flag.ScopeType == GlobalScope && flag.ScopeId == null)
            .Select(static flag => new { flag.Enabled, flag.ValueJson })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : Read(row.Enabled, row.ValueJson, Instant.FromDateTimeOffset(timeProvider.GetUtcNow()));
    }

    /// <summary>
    /// What a row of the mark says (<c>SUPUESTO</c> 218): the instant of its <paramref name="valueJson"/> when it is on, the value is exactly a JSON string
    /// with an instant in UTC (<see cref="InstantPattern.ExtendedIso"/>: <c>uuuu-MM-ddTHH:mm:ss</c>, up to nine digits of fractions, and <c>Z</c>) and that
    /// instant is not after <paramref name="now"/>; null ("sin marca") otherwise. Pure.
    /// </summary>
    /// <param name="enabled">Its <c>Enabled</c>.</param>
    /// <param name="valueJson">Its <c>ValueJson</c>.</param>
    /// <param name="now">The instant of the read.</param>
    internal static Instant? Read(bool enabled, string? valueJson, Instant now)
    {
        if (!enabled || string.IsNullOrWhiteSpace(valueJson))
        {
            return null;
        }

        string? text;
        try
        {
            using var document = JsonDocument.Parse(valueJson);
            if (document.RootElement.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            text = document.RootElement.GetString();
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // A JSON string with an unpaired surrogate escape parses but does not decode (review 5107720780 of #599): unreadable as well, so no mark.
            return null;
        }
        catch (ArgumentException)
        {
            // An unpaired surrogate stored as is in the text cannot be transcoded to UTF-8 (review 5107761369 of #599): unreadable too, so no mark.
            return null;
        }

        return text is not null && InstantPattern.ExtendedIso.Parse(text) is { Success: true, Value: var at } && at <= now ? at : null;
    }
}
