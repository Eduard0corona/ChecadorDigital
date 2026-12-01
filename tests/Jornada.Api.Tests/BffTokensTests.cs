using Jornada.Api.Auth;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>The locks of the refreshes of the BFF (SEC-026: the refreshes of one session are serialized, those of different sessions are not).</summary>
public sealed class BffTokensTests
{
    [Fact]
    public void The_refreshes_spread_over_all_the_64_locks_and_the_key_is_the_hash_never_the_token()
    {
        var identified = Enumerable.Range(0, 4096).Select(static i => (Token: "refresh-" + i, Identity: BffTokens.Identify("refresh-" + i))).ToList();

        // A stripe taken from a hexadecimal character would only reach 16 locks: one slow refresh would hold up a sixteenth of all the sessions.
        identified.Select(static entry => entry.Identity.Stripe).Distinct().Count().ShouldBe(64);
        identified.ShouldAllBe(static entry => entry.Identity.Stripe >= 0 && entry.Identity.Stripe < 64);
        identified.ShouldAllBe(static entry => entry.Identity.Key.Length == 64 && !entry.Identity.Key.Contains(entry.Token, StringComparison.Ordinal));
        BffTokens.Identify("refresh-1").ShouldBe(BffTokens.Identify("refresh-1"), "the same token always takes the same lock");
    }
}
