using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Employees;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Employees;

/// <summary>
/// The rule of <see cref="IOrganizationQueries.GetEscalationRecipientAsync"/> (RN-025, D63; BLK-F1-017 part 17d-3b): the manager only when the manager of
/// now was also the manager of the date of the workday, HR otherwise.
/// </summary>
public sealed class EscalationRecipientsTests
{
    private static readonly EmployeeId Boss = EmployeeId.From(Guid.Parse("0193a1b2-0000-7000-8000-0000000000b1"));

    private static readonly EmployeeId OtherBoss = EmployeeId.From(Guid.Parse("0193a1b2-0000-7000-8000-0000000000b2"));

    [Fact]
    public void D63_an_escalation_goes_to_the_manager_only_when_the_manager_of_now_was_also_the_manager_of_the_date_and_to_HR_otherwise()
    {
        EscalationRecipients.Of(Boss, Boss).ShouldBe(EscalationRecipient.Manager, "the date falls in their scope");
        EscalationRecipients.Of(Boss, OtherBoss).ShouldBe(EscalationRecipient.Hr, "a new manager sees from the transfer (D63)");
        EscalationRecipients.Of(Boss, null).ShouldBe(EscalationRecipient.Hr, "nobody was the manager of the date");
        EscalationRecipients.Of(null, Boss).ShouldBe(EscalationRecipient.Hr, "no manager now: a termination ended the assignment (D38)");
        EscalationRecipients.Of(null, null).ShouldBe(EscalationRecipient.Hr);
    }

    [Fact]
    public void The_categories_keep_their_values_on_the_wire()
    {
        // MissingPunchEscalatedV1 and the notice of Notifications carry them as numbers.
        Enum.GetValues<EscalationRecipient>().Select(static value => (value.ToString(), (int)value)).ShouldBe([("Manager", 0), ("Hr", 1)]);
    }
}
