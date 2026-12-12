extern alias Identity;

using Identity::Jornada.Identity.Activation;
using Identity::Jornada.Identity.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The lifetimes of the activation tickets (BLK-F1-009 part 9d-1; SEC-027, ADR-IMP-005): a ticket with a one-time password pending lives 5 minutes, and
/// a ticket of a proven code 15, measured with the <see cref="TimeProvider"/> of the host. No database: the ticket is all the state there is.
/// </summary>
public sealed class ActivationTicketsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SEC_027_a_ticket_with_a_one_time_password_lives_5_minutes_and_one_of_a_proven_code_15()
    {
        var time = new FakeTimeProvider(Start);
        var tickets = new ActivationTickets(new EphemeralDataProtectionProvider(), time);
        var code = Guid.CreateVersion7(Start);
        var pending = tickets.Pending(code, CodeChannel.Sms, "123456");
        var verified = tickets.Verified(code, CodeChannel.Sms);

        // The pending one: alive one second before its fifth minute, gone at it.
        time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        tickets.Read(pending, verified: false).ShouldNotBeNull().CodeId.ShouldBe(code);
        time.Advance(TimeSpan.FromSeconds(1));
        tickets.Read(pending, verified: false).ShouldBeNull();

        // The verified one: alive one second before its fifteenth minute, gone at it.
        tickets.Read(verified, verified: true).ShouldNotBeNull().CodeId.ShouldBe(code);
        time.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        tickets.Read(verified, verified: true).ShouldNotBeNull();
        time.Advance(TimeSpan.FromSeconds(1));
        tickets.Read(verified, verified: true).ShouldBeNull();
    }

    [Fact]
    public void SEC_027_a_ticket_is_read_only_at_its_own_stage_and_only_with_its_own_key()
    {
        var time = new FakeTimeProvider(Start);
        var tickets = new ActivationTickets(new EphemeralDataProtectionProvider(), time);
        var code = Guid.CreateVersion7(Start);
        var pending = tickets.Pending(code, CodeChannel.Email, "654321");
        var verified = tickets.Verified(code, null);

        tickets.Read(pending, verified: true).ShouldBeNull();
        tickets.Read(verified, verified: false).ShouldBeNull();
        new ActivationTickets(new EphemeralDataProtectionProvider(), time).Read(verified, verified: true).ShouldBeNull();
        tickets.Read(verified + "x", verified: true).ShouldBeNull();
        tickets.Read(new string('a', 2049), verified: true).ShouldBeNull();
    }
}
