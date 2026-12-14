using System.Globalization;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Compliance.Tests.Arco;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Persistence;

/// <summary>
/// The check constraints of the ARCO requests, their events, their resolutions and the runs of the tool come from the domain of part 33a-2 and the
/// vocabulary of 06 (BLK-F1-033 part 33b-2), so the database and the domain keep one rule: what the domain produces fits the tables, and what the domain
/// refuses the tables refuse too.
/// </summary>
public sealed class ArcoVocabularyTests
{
    [Fact]
    public void D56_the_values_of_the_columns_are_exactly_those_of_06_and_of_the_domain_in_their_order()
    {
        ArcoVocabulary.Kinds.ShouldBe(["Access", "Rectification", "Cancellation", "Opposition"]);
        ArcoVocabulary.Statuses.ShouldBe(["Received", "IdentityVerified", "InProgress", "Extended", "Answered", "Effected", "Rejected", "Withdrawn"]);
        ArcoVocabulary.Channels.ShouldBe(["App", "Web", "Email", "Paper"]);
        ArcoVocabulary.Intakes.ShouldBe(["SubjectPortal", "HumanResources", "ReceivedByJornada"]);
        ArcoVocabulary.Outcomes.ShouldBe(["Granted", "PartiallyGranted", "Denied"]);
        ArcoVocabulary.RejectionReasons.ShouldBe(["IdentityNotVerified", "RequesterNotEntitled", "RequirementsNotMet"]);
        ArcoVocabulary.Acts.ShouldBe(["Receive", "Forward", "VerifyIdentity", "BeginAnalysis", "Extend", "Respond", "Reject", "MarkEffected", "Withdraw"]);
        ArcoVocabulary.ActorKinds.ShouldBe(["User", "System", "Kiosk", "Support"], "the [E] block of 06 §1.4");
        ArcoVocabulary.ActingActorKinds.ShouldBe(["User", "Support"]);
        ArcoVocabulary.ActingActorKinds.ShouldBeSubsetOf(ArcoVocabulary.ActorKinds);
        ArcoVocabulary.Measures.ShouldBe(["Deliver", "ProposeCorrection", "EditWithAudit", "Block", "Suppress", "AssignAlternativeMethod", "ChangePreferences"]);

        // SUPUESTO of part 33b-2 (owner's question 4, still open): only the requests about the data of an employer; and its parts never include the system
        // (D56) nor the responsible of the own purposes of Jornada.
        ArcoVocabulary.Controllers.ShouldBe(["Employer"]);
        ArcoVocabulary.EventParts.ShouldBe(["Subject", "EmployerResponsible", "JornadaProcessor"]);
        ArcoVocabulary.UnforwardedStatuses.ShouldBe(["Received", "Withdrawn"]);
        ArcoVocabulary.UnforwardedStatuses.ShouldBeSubsetOf(ArcoVocabulary.Statuses);
    }

    [Fact]
    public void Every_value_fits_its_column_and_the_lengths_of_the_free_text_are_those_the_domain_checks()
    {
        foreach (var (values, length, column) in new (IReadOnlyList<string> Values, int Length, string Column)[]
        {
            (ArcoVocabulary.Kinds, ArcoVocabulary.KindLength, "ArcoRequest.Kind"),
            (ArcoVocabulary.Controllers, ArcoVocabulary.ControllerLength, "ArcoRequest.Controller"),
            (Enum.GetNames<ArcoController>(), ArcoVocabulary.ControllerLength, "ArcoRequest.Controller, once widened"),
            (ArcoVocabulary.Intakes, ArcoVocabulary.IntakeLength, "ArcoRequest.Intake"),
            (ArcoVocabulary.Channels, ArcoVocabulary.ChannelLength, "ArcoRequest.Channel"),
            (ArcoVocabulary.Statuses, ArcoVocabulary.StatusLength, "ArcoRequest.Status, ArcoRequestEvent.FromStatus and ToStatus"),
            (ArcoVocabulary.Outcomes, ArcoVocabulary.CodeLength, "OutcomeCode"),
            (ArcoVocabulary.RejectionReasons, ArcoVocabulary.CodeLength, "ArcoRequest.RejectionReasonCode"),
            (ArcoVocabulary.Acts, ArcoVocabulary.ActLength, "ArcoRequestEvent.Act"),
            (Enum.GetNames<ArcoParts>(), ArcoVocabulary.PartLength, "ArcoRequestEvent.ActedAs"),
            (ArcoVocabulary.ActorKinds, ArcoVocabulary.ActorKindLength, "ArcoRequestEvent.ActorKind"),
            (ArcoVocabulary.Measures, ArcoVocabulary.MeasureLength, "ArcoCommandRun.Measure"),
        })
        {
            foreach (var value in values)
            {
                value.Length.ShouldBeLessThanOrEqualTo(length, $"{column}: {value}");
                value.ShouldMatch("^[A-Za-z]+$", $"{column}: a name of an enum, stored as varchar with a binary collation");
            }
        }

        // 06: Folio vc(16), Kind vc(16), Channel vc(16), Status vc(24), OutcomeCode vc(32), RequestNoteText nvc(1000), Comment nvc(1000).
        (ArcoVocabulary.FolioLength, ArcoVocabulary.KindLength, ArcoVocabulary.ChannelLength, ArcoVocabulary.StatusLength, ArcoVocabulary.CodeLength)
            .ShouldBe((16, 16, 16, 24, 32));
        ArcoVocabulary.FolioLength.ShouldBe(ArcoFolio.MaxLength);
        ArcoFolio.Format(ArcoFolio.MaxNumber).Length.ShouldBe(ArcoVocabulary.FolioLength, "the largest folio fills the column");
        ArcoVocabulary.ExtensionReasonLength.ShouldBe(ArcoRequests.CommentMaxLength, "the reason of the extension, 06's Comment, where the domain checks it");
        (ArcoVocabulary.ExtensionReasonLength, ArcoVocabulary.RequestNoteTextLength).ShouldBe((1000, 1000));
    }

    [Fact]
    public void D56_the_folio_check_writes_the_folio_of_a_number_as_the_domain_does()
    {
        // CK_ArcoRequest_Folio in C#: 'A-' + RIGHT('000' + number, 4) below 10000, the number as it is from there on.
        static string Sql(long number)
        {
            var digits = number.ToString(CultureInfo.InvariantCulture);
            return "A-" + (number < 10000 ? ("000" + digits)[^4..] : digits);
        }

        foreach (var number in new long[] { 1, 7, 42, 999, 1000, 9999, 10000, 12345, 99_999, 1_000_000, ArcoFolio.MaxNumber })
        {
            Sql(number).ShouldBe(ArcoFolio.Format(number), $"{number}");
            ArcoFolio.IsWellFormed(Sql(number)).ShouldBeTrue();
        }

        ArcoVocabulary.FolioNumberCheck.ShouldBe("[FolioNumber] BETWEEN 1 AND 99999999999999");
        ArcoVocabulary.FolioCheck.ShouldBe(
            "[Folio] = 'A-' + CASE WHEN [FolioNumber] < 10000 THEN RIGHT('000' + CAST([FolioNumber] AS varchar(14)), 4) "
            + "ELSE CAST([FolioNumber] AS varchar(14)) END AND DATALENGTH([Folio]) = LEN([Folio])");
    }

    [Fact]
    public void D56_the_shape_of_each_status_is_exactly_what_the_acts_of_the_machine_leave()
    {
        // Every life the machine allows, from the state each intake is born in: what each status can have, and nothing it cannot.
        var reached = new HashSet<(ArcoRequestStatus Status, bool Extended, bool Answered, bool Rejected, bool Closed)>();
        var pending = new Stack<(ArcoRequestStatus Status, bool Extended, bool Answered, bool Rejected, bool Closed)>();
        foreach (var intake in Enum.GetValues<ArcoIntake>())
        {
            pending.Push((ArcoMachine.Start(intake), false, false, false, false));
        }

        while (pending.TryPop(out var state))
        {
            if (!reached.Add(state))
            {
                continue;
            }

            foreach (var row in ArcoMachine.Transitions.Where(row => row.From == state.Status))
            {
                pending.Push((
                    row.To,
                    state.Extended || row.Act == ArcoAct.Extend,
                    state.Answered || row.Act == ArcoAct.Respond,
                    state.Rejected || row.Act == ArcoAct.Reject,
                    state.Closed || row.Act is ArcoAct.Reject or ArcoAct.Withdraw or ArcoAct.MarkEffected));
            }
        }

        ArcoVocabulary.StatusShapes.Select(static shape => shape.Status).ShouldBe(Enum.GetValues<ArcoRequestStatus>(), "one shape per status, in order");
        foreach (var shape in ArcoVocabulary.StatusShapes)
        {
            var states = reached.Where(state => state.Status == shape.Status).ToList();
            states.ShouldNotBeEmpty($"{shape.Status} is reachable");
            states.ShouldAllBe(state => state.Answered == shape.Answered && state.Rejected == shape.Rejected && state.Closed == shape.Closed, $"{shape.Status}");
            bool[] extensions = shape.Extended is { } always ? [always] : [false, true];
            states.Select(static state => state.Extended).Distinct().Order().ShouldBe(extensions, ignoreOrder: false, $"{shape.Status}: the extension it may have, and only that");
            shape.Closed.ShouldBe(ArcoMachine.IsTerminal(shape.Status), $"{shape.Status}: closed exactly when terminal");
        }

        // And the requests the domain itself leads to each status fit the shape of it.
        var extended = ArcoFixture.InState(ArcoRequestStatus.Extended);
        var answeredLater = ArcoRequests.Respond(
            extended, ArcoFixture.Hr, ArcoFixture.MondayMorning.Plus(Duration.FromDays(30)), ArcoFixture.CancellationDecisions, ArcoFixture.Context).Request;
        foreach (var request in Enum.GetValues<ArcoRequestStatus>().Select(ArcoFixture.InState).Append(answeredLater))
        {
            var shape = ArcoVocabulary.StatusShapes.Single(shape => shape.Status == request.Status);
            if (shape.Extended is { } has)
            {
                (request.ExtendedAt is not null).ShouldBe(has, $"{request.Status}: CK_ArcoRequest_Extension");
            }

            (request.AnsweredAt is not null).ShouldBe(shape.Answered, $"{request.Status}: CK_ArcoRequest_Answer");
            (request.Outcome is not null).ShouldBe(shape.Answered, $"{request.Status}: CK_ArcoRequest_Answer");
            (request.Deadlines.EffectDue is not null).ShouldBe(shape.Answered, $"{request.Status}: CK_ArcoRequest_Answer");
            (request.RejectionReason is not null).ShouldBe(shape.Rejected, $"{request.Status}: CK_ArcoRequest_Rejection");
            (request.ClosedAt is not null).ShouldBe(shape.Closed, $"{request.Status}: CK_ArcoRequest_Closed");
            Deadlines(request.Deadlines).ShouldBeTrue($"{request.Status}: CK_ArcoRequest_Deadlines");
        }
    }

    [Fact]
    public void D56_PRV_021_the_events_are_the_receipts_and_the_rows_of_the_machine_and_each_act_happens_once_in_a_life()
    {
        ArcoVocabulary.EventRows.Count.ShouldBe(3 + ArcoMachine.Transitions.Count, "a receipt per intake and the nineteen rows of the machine");
        ArcoVocabulary.EventRows.Where(static row => row.Act == ArcoAct.Receive).ShouldBe(new (ArcoAct, ArcoRequestStatus?, ArcoRequestStatus, ArcoParts)[]
        {
            (ArcoAct.Receive, null, ArcoRequestStatus.IdentityVerified, ArcoParts.Subject),
            (ArcoAct.Receive, null, ArcoRequestStatus.Received, ArcoParts.EmployerResponsible),
            (ArcoAct.Receive, null, ArcoRequestStatus.Received, ArcoParts.JornadaProcessor),
        });
        ArcoVocabulary.EventRows.ShouldAllBe(row => (row.From == null) == (row.Act == ArcoAct.Receive), "only the receipt has no state before it");
        ArcoVocabulary.EventRows.ShouldAllBe(row => row.Part != ArcoParts.System && row.Part != ArcoParts.JornadaResponsible);

        // No row goes back to Received but the forward, which stays in it: a request from the portal, born verified, is never Received.
        ArcoMachine.Transitions.Where(static row => row.To == ArcoRequestStatus.Received)
            .ShouldAllBe(row => row.From == ArcoRequestStatus.Received && row.Act == ArcoAct.Forward);

        // Every path of the machine from a receipt repeats no act (the forward, its one loop, happens once): what UQ (TenantId, ArcoRequestId, Act) holds.
        var paths = 0;
        void Walk(ArcoRequestStatus status, IReadOnlySet<ArcoAct> done)
        {
            var next = ArcoMachine.Transitions.Where(row => row.From == status && !(row.Act == ArcoAct.Forward && done.Contains(ArcoAct.Forward))).ToList();
            if (next.Count == 0)
            {
                paths++;
                return;
            }

            foreach (var row in next)
            {
                done.ShouldNotContain(row.Act, $"{row.Act} again after {string.Join(", ", done)}");
                Walk(row.To, new HashSet<ArcoAct>(done) { row.Act });
            }
        }

        foreach (var intake in Enum.GetValues<ArcoIntake>())
        {
            Walk(ArcoMachine.Start(intake), new HashSet<ArcoAct> { ArcoAct.Receive });
        }

        paths.ShouldBeGreaterThan(0);

        // What the domain records fits a row: the receipt of each intake, the forward, and every act of a life.
        foreach (var (draft, by) in new (ArcoIntakeDraft, ArcoActor)[]
        {
            (ArcoFixture.HrDraft(), ArcoFixture.Hr),
            (ArcoFixture.PortalDraft(ArcoFixture.MondayMorning), ArcoFixture.Worker),
            (ArcoFixture.JornadaDraft(), ArcoFixture.JornadaOperator),
        })
        {
            var step = ArcoRequests.Receive(Guid.Parse("0193b7a0-0000-7000-8000-0000000a0001"), "A-0001", draft, by, draft.ReceivedAt, ArcoFixture.Context);
            ArcoVocabulary.EventRows.ShouldContain(Row(step.Event!), $"the receipt of {draft.Intake}");
            Deadlines(step.Request.Deadlines).ShouldBeTrue($"{draft.Intake}: CK_ArcoRequest_Deadlines");
            (step.Request.Deadlines.ForwardDue is not null).ShouldBe(step.Request.NeedsForward, $"{draft.Intake}: CK_ArcoRequest_Forward");
        }

        var received = ArcoFixture.Receive(ArcoFixture.JornadaDraft(), ArcoFixture.JornadaOperator);
        var forward = ArcoRequests.Forward(received, ArcoFixture.JornadaOperator, ArcoFixture.MondayMorning.Plus(Duration.FromHours(1)));
        ArcoVocabulary.EventRows.ShouldContain(Row(forward.Event!), "the forward");
        var withdrawn = ArcoRequests.Withdraw(received, ArcoFixture.Worker, ArcoFixture.MondayMorning.Plus(Duration.FromHours(1)));
        (withdrawn.Request.Status.ToString(), withdrawn.Request.ForwardedAt).ShouldBe(("Withdrawn", (Instant?)null), "withdrawn before the forward");
        ArcoVocabulary.UnforwardedStatuses.ShouldContain(withdrawn.Request.Status.ToString());
        ArcoRequests.VerifyIdentity(received, ArcoFixture.Hr, ArcoFixture.MondayMorning.Plus(Duration.FromHours(1))).Refusal
            .ShouldBe(ArcoRefusal.NotForwardedYet, "every act of the responsible waits for the forward: CK_ArcoRequest_Forward");
    }

    [Fact]
    public void D56_a_run_executes_on_a_category_only_a_measure_the_matrix_offers_for_it()
    {
        ArcoVocabulary.CategoryMeasures.Select(static entry => entry.Category).ShouldBe(Enum.GetValues<DataCategory>());
        foreach (var (category, measures) in ArcoVocabulary.CategoryMeasures)
        {
            measures.ShouldBe(ArcoMatrix.MeasuresOf(category).Order(), ignoreOrder: false, $"{category}");
            measures.ShouldNotContain(ArcoMeasure.None);
            measures.ShouldContain(ArcoMeasure.Deliver, $"{category}: the access delivers every category");
        }

        ArcoVocabulary.CategoryMeasures.SelectMany(static entry => entry.Measures).Select(static measure => measure.ToString()).Distinct()
            .ShouldBe(ArcoVocabulary.Measures, ignoreOrder: true, "every measure the tool runs is offered for some category");
        ArcoMatrix.MeasuresOf(DataCategory.TimeRecord).ShouldNotContain(ArcoMeasure.Suppress, "PRV-019: the record of the workday is never suppressed");
    }

    [Fact]
    public void The_check_constraints_are_written_from_the_vocabulary_and_each_lets_through_what_another_check_refuses()
    {
        const string Statuses = "'Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered', 'Effected', 'Rejected', 'Withdrawn'";
        ArcoVocabulary.ControllerCheck.ShouldBe("[Controller] IN ('Employer')");
        ArcoVocabulary.StatusCheck.ShouldBe($"[Status] IN ({Statuses})");
        ArcoVocabulary.ChannelOfIntakeCheck.ShouldBe(
            "[Intake] NOT IN ('SubjectPortal', 'HumanResources', 'ReceivedByJornada') OR [Channel] NOT IN ('App', 'Web', 'Email', 'Paper') "
            + "OR ([Intake] = 'SubjectPortal' AND [Channel] IN ('App', 'Web')) OR ([Intake] = 'HumanResources' AND [Channel] IN ('Email', 'Paper')) "
            + "OR ([Intake] = 'ReceivedByJornada' AND [Channel] IN ('Email', 'Paper'))");
        ArcoVocabulary.PortalCheck.ShouldBe(
            "[Intake] <> 'SubjectPortal' OR ([SubjectEmployeeId] IS NOT NULL AND [RequesterIsSubject] = 1 AND [Status] <> 'Received')");
        ArcoVocabulary.ForwardCheck.ShouldBe(
            $"[Intake] NOT IN ('SubjectPortal', 'HumanResources', 'ReceivedByJornada') OR [Controller] NOT IN ('Employer') OR [Status] NOT IN ({Statuses}) "
            + "OR (([Intake] = 'ReceivedByJornada' AND [Controller] = 'Employer') AND [ForwardDueDate] IS NOT NULL "
            + "AND ([ForwardedAtUtc] IS NOT NULL OR [Status] IN ('Received', 'Withdrawn'))) "
            + "OR (NOT ([Intake] = 'ReceivedByJornada' AND [Controller] = 'Employer') AND [ForwardDueDate] IS NULL AND [ForwardedAtUtc] IS NULL)");
        ArcoVocabulary.OrderCheck.ShouldBe(
            "[ForwardedAtUtc] >= [ReceivedAtUtc] AND [ExtendedAtUtc] >= [ReceivedAtUtc] AND [ExtendedAtUtc] >= [ForwardedAtUtc] "
            + "AND [AnsweredAtUtc] >= [ReceivedAtUtc] AND [AnsweredAtUtc] >= [ForwardedAtUtc] AND [AnsweredAtUtc] >= [ExtendedAtUtc] "
            + "AND [ClosedAtUtc] >= [ReceivedAtUtc] AND [ClosedAtUtc] >= [ForwardedAtUtc] AND [ClosedAtUtc] >= [ExtendedAtUtc] AND [ClosedAtUtc] >= [AnsweredAtUtc]");
        ArcoVocabulary.ExtensionCheck.ShouldBe(
            $"[Status] NOT IN ({Statuses}) OR [Status] IN ('Answered', 'Effected', 'Rejected', 'Withdrawn') "
            + "OR ([Status] IN ('Extended') AND [ExtendedAtUtc] IS NOT NULL) OR ([Status] IN ('Received', 'IdentityVerified', 'InProgress') AND [ExtendedAtUtc] IS NULL)");
        ArcoVocabulary.ExtensionReasonCheck.ShouldBe("[ExtensionReason] IS NULL OR ([ExtendedAtUtc] IS NOT NULL AND LEN([ExtensionReason]) > 0)");
        ArcoVocabulary.ClosedCheck.ShouldBe(
            $"[Status] NOT IN ({Statuses}) OR ([Status] IN ('Effected', 'Rejected', 'Withdrawn') AND [ClosedAtUtc] IS NOT NULL) "
            + "OR ([Status] IN ('Received', 'IdentityVerified', 'InProgress', 'Extended', 'Answered') AND [ClosedAtUtc] IS NULL)");
        ArcoVocabulary.ActedAsCheck.ShouldBe("[ActedAs] IN ('Subject', 'EmployerResponsible', 'JornadaProcessor')");
        ArcoVocabulary.ActorCheck.ShouldBe(
            "[ActorKind] NOT IN ('User', 'System', 'Kiosk', 'Support') "
            + "OR ([ActorKind] = 'User' AND [ActorUserId] IS NOT NULL AND [OnBehalfOfUserId] IS NULL) "
            + "OR ([ActorKind] = 'Support' AND [ActorUserId] IS NOT NULL AND [OnBehalfOfUserId] IS NOT NULL)");
        ArcoVocabulary.TransitionCheck.ShouldStartWith(
            $"[Act] NOT IN ('Receive', 'Forward', 'VerifyIdentity', 'BeginAnalysis', 'Extend', 'Respond', 'Reject', 'MarkEffected', 'Withdraw') "
            + $"OR ([FromStatus] IS NOT NULL AND [FromStatus] NOT IN ({Statuses})) OR [ToStatus] NOT IN ({Statuses}) "
            + "OR [ActedAs] NOT IN ('Subject', 'EmployerResponsible', 'JornadaProcessor') "
            + "OR ([FromStatus] IS NULL AND (([Act] = 'Receive' AND [ToStatus] = 'IdentityVerified' AND [ActedAs] IN ('Subject')) "
            + "OR ([Act] = 'Receive' AND [ToStatus] = 'Received' AND [ActedAs] IN ('EmployerResponsible', 'JornadaProcessor')))) "
            + "OR ([FromStatus] IS NOT NULL AND (([Act] = 'Forward' AND [FromStatus] = 'Received' AND [ToStatus] = 'Received' AND [ActedAs] IN ('JornadaProcessor'))");
        ArcoVocabulary.TransitionCheck.ShouldContain(
            "([Act] = 'Withdraw' AND [FromStatus] = 'Extended' AND [ToStatus] = 'Withdrawn' AND [ActedAs] IN ('Subject', 'EmployerResponsible'))");
        ArcoVocabulary.CanonicalVersionCheck.ShouldBe("[CanonicalVersion] BETWEEN 1 AND 1");
        ArcoVocabulary.CanonicalJsonCheck.ShouldBe("ISJSON([CanonicalJson], OBJECT) = 1");
        ArcoVocabulary.MeasureCheck.ShouldNotContain("'None'");
        ArcoVocabulary.MeasureOfCategoryCheck.ShouldContain("([DataCategory] IN ('RiskSignals', 'Audit') AND [Measure] IN ('Deliver'))");
        ArcoVocabulary.RunCompletedCheck.ShouldBe("[CompletedAtUtc] >= [StartedAtUtc]");
        ArcoVocabulary.CountsCheck.ShouldBe("[ItemCount] >= 0 AND [HeldCount] >= 0");
    }

    // CK_ArcoRequest_Deadlines over the deadlines of the domain.
    private static bool Deadlines(ArcoDeadlines deadlines) =>
        deadlines.PreventiveAlertOn > deadlines.ReceivedOn
        && deadlines.ResponseDue > deadlines.PreventiveAlertOn
        && (deadlines.ForwardDue is not { } forward || (forward > deadlines.ReceivedOn && forward < deadlines.ResponseDue))
        && (deadlines.EffectDue is not { } effect || effect > deadlines.ReceivedOn);

    private static (ArcoAct Act, ArcoRequestStatus? From, ArcoRequestStatus To, ArcoParts Part) Row(ArcoRequestEvent change) =>
        (change.Act, change.From, change.To, change.ActedAs);
}
