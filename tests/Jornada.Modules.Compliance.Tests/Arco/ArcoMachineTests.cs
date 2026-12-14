using Jornada.Modules.Compliance.Domain.Arco;

namespace Jornada.Modules.Compliance.Tests.Arco;

/// <summary>
/// The life of an ARCO request over the eight states of 06 ENT-ArcoRequest (PRV-018, D56): every state against every act, the terminal states, one
/// extension, nothing automatic, nobody deciding their own request, and the responsible of the employer apart from the one of Jornada.
/// </summary>
public sealed class ArcoMachineTests
{
    private const string Invalid = "InvalidStateTransition";

    private const string Resolved = "RequestAlreadyResolved";

    /// <summary>
    /// The expected machine, written apart from its rows: per state, what each act of <see cref="ArcoAct"/> (in its order: Receive, Forward,
    /// VerifyIdentity, BeginAnalysis, Extend, Respond, Reject, MarkEffected, Withdraw) leaves, or why it is refused.
    /// </summary>
    private static readonly Dictionary<ArcoRequestStatus, string[]> Expected = new()
    {
        [ArcoRequestStatus.Received] = [Invalid, "Received", "IdentityVerified", Invalid, Invalid, Invalid, "Rejected", Invalid, "Withdrawn"],
        [ArcoRequestStatus.IdentityVerified] = [Invalid, Invalid, Invalid, "InProgress", Invalid, Invalid, "Rejected", Invalid, "Withdrawn"],
        [ArcoRequestStatus.InProgress] = [Invalid, Invalid, Invalid, Invalid, "Extended", "Answered", "Rejected", Invalid, "Withdrawn"],
        [ArcoRequestStatus.Extended] = [Invalid, Invalid, Invalid, Invalid, Invalid, "Answered", "Rejected", Invalid, "Withdrawn"],
        [ArcoRequestStatus.Answered] = [Resolved, Resolved, Resolved, Resolved, Resolved, Resolved, Resolved, "Effected", Resolved],
        [ArcoRequestStatus.Effected] = [Resolved, Resolved, Resolved, Resolved, Resolved, Resolved, Resolved, Resolved, Resolved],
        [ArcoRequestStatus.Rejected] = [Resolved, Resolved, Resolved, Resolved, Resolved, Resolved, Resolved, Resolved, Resolved],
        [ArcoRequestStatus.Withdrawn] = [Resolved, Resolved, Resolved, Resolved, Resolved, Resolved, Resolved, Resolved, Resolved],
    };

    /// <summary>Every state of 06 against every act, by name (the types of the core are internal).</summary>
    public static TheoryData<string, string> EveryStateAndAct()
    {
        var data = new TheoryData<string, string>();
        foreach (var status in Enum.GetNames<ArcoRequestStatus>())
        {
            foreach (var act in Enum.GetNames<ArcoAct>())
            {
                data.Add(status, act);
            }
        }

        return data;
    }

    [Fact]
    public void The_states_are_the_eight_of_06_in_its_order_and_the_expected_machine_covers_them_all()
    {
        Enum.GetNames<ArcoRequestStatus>().ShouldBe(
            ["Received", "IdentityVerified", "InProgress", "Extended", "Answered", "Effected", "Rejected", "Withdrawn"]);
        Expected.Keys.ShouldBe(Enum.GetValues<ArcoRequestStatus>(), ignoreOrder: true);
        Expected.Values.ShouldAllBe(row => row.Length == Enum.GetValues<ArcoAct>().Length);
    }

    [Theory]
    [MemberData(nameof(EveryStateAndAct))]
    public void PRV_018_every_state_against_every_act_moves_or_refuses_as_the_machine_says(string fromName, string actName)
    {
        var from = Enum.Parse<ArcoRequestStatus>(fromName);
        var act = Enum.Parse<ArcoAct>(actName);
        var expected = Expected[from][(int)act];
        var parts = act switch
        {
            ArcoAct.Forward => ArcoParts.JornadaProcessor,
            ArcoAct.Withdraw => ArcoParts.Subject,
            _ => ArcoParts.EmployerResponsible,
        };

        var (refusal, transition) = ArcoMachine.Decide(from, ArcoController.Employer, act, parts);

        if (expected is Invalid or Resolved)
        {
            refusal.ToString().ShouldBe(expected);
            transition.ShouldBeNull();
            ArcoMachine.Next(from, act).ShouldBeNull();
        }
        else
        {
            refusal.ShouldBe(ArcoRefusal.None);
            transition.ShouldNotBeNull().To.ToString().ShouldBe(expected);
            ArcoMachine.Next(from, act).ToString().ShouldBe(expected);
        }
    }

    /// <summary>Every state of 06, by name, for the acts more than one part plays.</summary>
    public static TheoryData<string> EveryState() => [.. Enum.GetNames<ArcoRequestStatus>()];

    [Theory]
    [MemberData(nameof(EveryState))]
    public void SUPUESTO_a_withdrawal_received_by_mail_or_on_paper_is_registered_by_the_responsible_where_the_person_may_withdraw(string fromName)
    {
        // The exhaustive theory plays Withdraw as the person; HR registering a withdrawal it received is another row in each state (note §8).
        var from = Enum.Parse<ArcoRequestStatus>(fromName);
        var expected = Expected[from][(int)ArcoAct.Withdraw];

        var (refusal, transition) = ArcoMachine.Decide(from, ArcoController.Employer, ArcoAct.Withdraw, ArcoParts.EmployerResponsible);

        if (expected is Invalid or Resolved)
        {
            refusal.ToString().ShouldBe(expected);
            transition.ShouldBeNull();
        }
        else
        {
            refusal.ShouldBe(ArcoRefusal.None);
            transition.ShouldNotBeNull().To.ToString().ShouldBe(expected);
        }
    }

    [Fact]
    public void A_request_is_born_identity_verified_from_the_portal_and_received_otherwise()
    {
        ArcoMachine.Start(ArcoIntake.SubjectPortal).ShouldBe(ArcoRequestStatus.IdentityVerified, "an authenticated session (note §4, SUPUESTO 4)");
        ArcoMachine.Start(ArcoIntake.HumanResources).ShouldBe(ArcoRequestStatus.Received);
        ArcoMachine.Start(ArcoIntake.ReceivedByJornada).ShouldBe(ArcoRequestStatus.Received);
    }

    [Fact]
    public void Effected_rejected_and_withdrawn_are_terminal_and_every_other_state_reaches_one()
    {
        Enum.GetValues<ArcoRequestStatus>().Where(ArcoMachine.IsTerminal)
            .ShouldBe([ArcoRequestStatus.Effected, ArcoRequestStatus.Rejected, ArcoRequestStatus.Withdrawn]);
        ArcoMachine.Transitions.ShouldAllBe(row => !ArcoMachine.IsTerminal(row.From));

        foreach (var status in Enum.GetValues<ArcoRequestStatus>().Where(status => !ArcoMachine.IsTerminal(status)))
        {
            Reachable(status).Any(ArcoMachine.IsTerminal).ShouldBeTrue($"{status} leads to a terminal state");
        }

        var born = Reachable(ArcoRequestStatus.Received).Concat(Reachable(ArcoRequestStatus.IdentityVerified)).ToHashSet();
        born.ShouldBe(Enum.GetValues<ArcoRequestStatus>(), ignoreOrder: true, "every state of 06 is reachable from a request that was received");
    }

    [Fact]
    public void D56_nothing_is_automatic_the_system_plays_no_row_and_moves_no_request()
    {
        foreach (var status in Enum.GetValues<ArcoRequestStatus>())
        {
            foreach (var act in Enum.GetValues<ArcoAct>())
            {
                ArcoMachine.Decide(status, ArcoController.Employer, act, ArcoParts.System).Refusal.ShouldNotBe(ArcoRefusal.None, $"{status} {act}");
            }
        }
    }

    [Fact]
    public void D56_the_term_to_answer_is_extended_at_most_once_and_only_while_it_is_analysed()
    {
        ArcoMachine.Transitions.Where(row => row.Act == ArcoAct.Extend).ShouldHaveSingleItem().From.ShouldBe(ArcoRequestStatus.InProgress);
        ArcoMachine.Decide(ArcoRequestStatus.Extended, ArcoController.Employer, ArcoAct.Extend, ArcoParts.EmployerResponsible).Refusal
            .ShouldBe(ArcoRefusal.InvalidStateTransition, "06: ExtendedAtUtc, una vez");
        ArcoMachine.Decide(ArcoRequestStatus.Received, ArcoController.Employer, ArcoAct.Extend, ArcoParts.EmployerResponsible).Refusal
            .ShouldBe(ArcoRefusal.InvalidStateTransition, "an extended request has a verified identity");
    }

    [Fact]
    public void SUPUESTO_19_the_responsible_who_is_the_person_does_not_decide_but_may_withdraw_as_the_person()
    {
        const ArcoParts both = ArcoParts.EmployerResponsible | ArcoParts.Subject;

        ArcoMachine.Decide(ArcoRequestStatus.Received, ArcoController.Employer, ArcoAct.VerifyIdentity, both).Refusal.ShouldBe(ArcoRefusal.ConflictOfInterest);
        ArcoMachine.Decide(ArcoRequestStatus.InProgress, ArcoController.Employer, ArcoAct.Respond, both).Refusal.ShouldBe(ArcoRefusal.ConflictOfInterest);
        ArcoMachine.Decide(ArcoRequestStatus.InProgress, ArcoController.Employer, ArcoAct.Extend, both).Refusal.ShouldBe(ArcoRefusal.ConflictOfInterest);
        ArcoMachine.Decide(ArcoRequestStatus.Answered, ArcoController.Employer, ArcoAct.MarkEffected, both).Refusal.ShouldBe(ArcoRefusal.ConflictOfInterest);

        var (refusal, transition) = ArcoMachine.Decide(ArcoRequestStatus.InProgress, ArcoController.Employer, ArcoAct.Withdraw, both);
        refusal.ShouldBe(ArcoRefusal.None);
        transition.ShouldNotBeNull().Role.ShouldBe(ArcoRole.Subject);
    }

    [Fact]
    public void D56_the_responsible_of_the_employer_never_decides_a_request_of_Jornada_and_Jornada_never_one_of_the_employer()
    {
        ArcoMachine.Decide(ArcoRequestStatus.InProgress, ArcoController.Employer, ArcoAct.Respond, ArcoParts.JornadaResponsible).Refusal
            .ShouldBe(ArcoRefusal.Forbidden);
        ArcoMachine.Decide(ArcoRequestStatus.InProgress, ArcoController.Employer, ArcoAct.Respond, ArcoParts.JornadaProcessor).Refusal
            .ShouldBe(ArcoRefusal.Forbidden, "PRV-021: Jornada no resuelve el fondo");
        ArcoMachine.Decide(ArcoRequestStatus.InProgress, ArcoController.Jornada, ArcoAct.Respond, ArcoParts.EmployerResponsible).Refusal
            .ShouldBe(ArcoRefusal.Forbidden);
        ArcoMachine.Decide(ArcoRequestStatus.InProgress, ArcoController.Jornada, ArcoAct.Respond, ArcoParts.JornadaResponsible).Refusal
            .ShouldBe(ArcoRefusal.None);
        ArcoMachine.Decide(ArcoRequestStatus.InProgress, (ArcoController)9, ArcoAct.Respond, ArcoParts.EmployerResponsible | ArcoParts.JornadaResponsible).Refusal
            .ShouldBe(ArcoRefusal.Forbidden, "a controller the code does not know has no responsible");
    }

    private static HashSet<ArcoRequestStatus> Reachable(ArcoRequestStatus from)
    {
        var seen = new HashSet<ArcoRequestStatus> { from };
        var pending = new Queue<ArcoRequestStatus>([from]);
        while (pending.TryDequeue(out var status))
        {
            foreach (var row in ArcoMachine.Transitions.Where(row => row.From == status && seen.Add(row.To)))
            {
                pending.Enqueue(row.To);
            }
        }

        return seen;
    }
}
