using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// A signal added after the punch (BLK-F1-018 part 18b; 05 §7.1 step 9, RN-143, RN-144, RN-180): which signals a detector after the punch may add, what
/// each one leaves in the score and the status of the punch, the names of the signals on the wire and the body of <c>PunchSignalAdded</c> (06 §5.3).
/// </summary>
public sealed class SignalEscalationTests
{
    private static readonly ReviewThresholds Defaults = new(Severity.Medium, RiskScoreThreshold: 50, JustificationOnHigh: false);

    [Fact]
    public void A_detector_after_the_punch_adds_only_the_signals_06_gives_to_one_with_a_severity_of_their_catalogue()
    {
        foreach (var definition in RiskSignals.Catalogue)
        {
            foreach (var severity in Enum.GetValues<Severity>())
            {
                var expected = definition.Detection == SignalDetection.Async && (severity == definition.Default || severity == definition.Otherwise);
                SignalEscalation.Accepts(new RiskSignal(definition.Code, severity)).ShouldBe(expected, $"{definition.Code} {severity}");
            }
        }

        // The ones of 05 §7.1 step 9 by name: PunchDuringAbsence on vacation (Info) or on sick leave (High), never Medium; the punch path detects the others.
        SignalEscalation.Accepts(RiskSignals.PunchDuringAbsence(sickLeave: true)).ShouldBeTrue();
        SignalEscalation.Accepts(RiskSignals.PunchDuringAbsence(sickLeave: false)).ShouldBeTrue();
        SignalEscalation.Accepts(new RiskSignal(RiskSignalCode.PunchDuringAbsence, Severity.Medium)).ShouldBeFalse();
        SignalEscalation.Accepts(RiskSignals.Of(RiskSignalCode.ImpossibleTravel)).ShouldBeTrue();
        SignalEscalation.Accepts(RiskSignals.Of(RiskSignalCode.EvidenceNotReceived)).ShouldBeTrue();
        SignalEscalation.Accepts(RiskSignals.Of(RiskSignalCode.OutOfSequence)).ShouldBeFalse("06 §3.6.1 gives it to the punch path");
        SignalEscalation.Accepts(RiskSignals.Of(RiskSignalCode.MockLocationDetected)).ShouldBeFalse();
    }

    [Fact]
    public void RN_022_Attendance_also_adds_OutOfSequence_with_its_severity_and_nothing_else_of_the_punch_path()
    {
        foreach (var definition in RiskSignals.Catalogue)
        {
            foreach (var severity in Enum.GetValues<Severity>())
            {
                var signal = new RiskSignal(definition.Code, severity);
                var expected = SignalEscalation.Accepts(signal) || (definition.Code == RiskSignalCode.OutOfSequence && severity == Severity.Medium);
                SignalEscalation.AcceptsFromAttendance(signal).ShouldBe(expected, $"{definition.Code} {severity}");
            }
        }

        SignalEscalation.AcceptsFromAttendance(RiskSignals.Of(RiskSignalCode.OutOfSequence)).ShouldBeTrue("the recalculation pairs the punches again (part 18e)");
        SignalEscalation.AcceptsFromAttendance(new RiskSignal(RiskSignalCode.OutOfSequence, Severity.High)).ShouldBeFalse();
        SignalEscalation.AcceptsFromAttendance(RiskSignals.Of(RiskSignalCode.NearDuplicate)).ShouldBeFalse("only OutOfSequence of the punch path");
        SignalEscalation.AcceptsFromAttendance(RiskSignals.PunchDuringAbsence(sickLeave: true)).ShouldBeTrue();
    }

    // The internal types of the module cannot be parameters of a public test, so each row names them.
    public static TheoryData<string, int, string?, string, string, int, string, string?> Additions() => new()
    {
        // status, score before, max before, signal, severity, score after, max after, status it leaves
        { "Valid", 0, null, "PunchDuringAbsence", "High", 60, "High", "UnderReview" },
        { "Valid", 0, null, "ImpossibleTravel", "Medium", 30, "Medium", "UnderReview" },
        { "Valid", 30, "Medium", "PunchDuringAbsence", "Info", 30, "Medium", null },
        { "Valid", 40, "Low", "KioskBurstPunches", "Low", 50, "Low", "UnderReview" },
        { "Valid", 30, "Low", "KioskBurstPunches", "Low", 40, "Low", null },
        { "Valid", 60, "High", "PunchDuringAbsence", "Info", 60, "High", null },
        { "Valid", 60, "High", "KioskBurstPunches", "Low", 70, "High", "UnderReview" },
        { "Valid", 0, null, "OutOfSequence", "Medium", 30, "Medium", "UnderReview" },
        { "UnderReview", 30, "Medium", "PunchDuringAbsence", "High", 90, "High", null },
        { "Invalidated", 0, null, "PunchDuringAbsence", "High", 60, "High", null },
    };

    [Theory]
    [MemberData(nameof(Additions))]
    public void RN_144_a_signal_adds_its_weight_and_sends_a_valid_punch_to_review_by_itself_and_never_changes_another_status(
        string status, int score, string? max, string code, string severity, int scoreAfter, string maxAfter, string? leaves)
    {
        var addition = SignalEscalation.Of(
            Enum.Parse<PunchStatus>(status),
            score,
            max is null ? null : Enum.Parse<Severity>(max),
            new RiskSignal(Enum.Parse<RiskSignalCode>(code), Enum.Parse<Severity>(severity)),
            Defaults);

        addition.ShouldBe(new SignalAddition(scoreAfter, Enum.Parse<Severity>(maxAfter), leaves is null ? null : Enum.Parse<PunchStatus>(leaves)));
    }

    [Fact]
    public void The_thresholds_are_the_ones_of_the_policies_of_the_worker()
    {
        var travel = RiskSignals.Of(RiskSignalCode.ImpossibleTravel);
        SignalEscalation.Of(PunchStatus.Valid, 0, null, travel, Defaults with { ReviewMinSeverity = Severity.High }).Escalated
            .ShouldBeNull("Medium is under a review_min_severity of High and 30 under 50");
        SignalEscalation.Of(PunchStatus.Valid, 0, null, travel, Defaults with { ReviewMinSeverity = Severity.High, RiskScoreThreshold = 30 }).Escalated
            .ShouldBe(PunchStatus.UnderReview, "30 reaches a risk_score_threshold of 30");
        SignalEscalation.Of(PunchStatus.Valid, 0, null, RiskSignals.PunchDuringAbsence(sickLeave: false), Defaults with { ReviewMinSeverity = Severity.Info })
            .Escalated.ShouldBe(PunchStatus.UnderReview, "an Info reaches a review_min_severity of Info");
        Should.Throw<ArgumentOutOfRangeException>(() => SignalEscalation.Of(PunchStatus.Valid, -1, null, travel, Defaults));
    }

    [Fact]
    public void Each_signal_of_the_catalogue_has_the_number_of_its_place_on_the_wire_and_back()
    {
        var catalogue = RiskSignals.Catalogue.Select(static definition => definition.Code).ToList();
        Enum.GetValues<SignalCode>().Length.ShouldBe(catalogue.Count);
        for (var place = 0; place < catalogue.Count; place++)
        {
            var wire = PunchCodes.CodeOf(catalogue[place]);
            ((int)wire).ShouldBe(place, catalogue[place].ToString());
            wire.ToString().ShouldBe(catalogue[place].ToString());
            PunchCodes.SignalOf(wire).ShouldBe(catalogue[place]);
        }

        PunchCodes.SignalOf((SignalCode)catalogue.Count).ShouldBeNull("a number of a newer sender");
        PunchCodes.SignalOf((SignalCode)(-1)).ShouldBeNull();
    }

    [Fact]
    public void Each_severity_and_each_reason_of_a_change_has_the_one_of_the_same_name_on_the_wire()
    {
        foreach (var severity in Enum.GetValues<Severity>())
        {
            PunchCodes.CodeOf(severity).ToString().ShouldBe(severity.ToString());
            PunchCodes.SeverityOf(PunchCodes.CodeOf(severity)).ShouldBe(severity);
        }

        PunchCodes.SeverityOf((SignalSeverityCode)4).ShouldBeNull();
        Enum.GetValues<SignalSeverityCode>().Length.ShouldBe(Enum.GetValues<Severity>().Length);
        foreach (var reason in Enum.GetValues<PunchStatusChangeReason>())
        {
            PunchCodes.CodeOf(reason).ToString().ShouldBe(reason.ToString());
        }

        Enum.GetValues<PunchStatusChangeReasonCode>().Length.ShouldBe(Enum.GetValues<PunchStatusChangeReason>().Length);
    }

    [Fact]
    public void The_fact_PunchSignalAdded_names_the_punch_the_signal_its_severity_and_its_detector_and_never_what_it_measured()
    {
        var punch = Guid.CreateVersion7();
        var row = RiskSignalVocabulary.AsyncRow(
            punch, EmployeeId.From(Guid.CreateVersion7()), RiskSignals.PunchDuringAbsence(sickLeave: true), Guid.CreateVersion7(), new DateTime(2027, 3, 10, 15, 0, 0, DateTimeKind.Utc));
        row.ShouldSatisfyAllConditions(
            () => (row.SignalCode, row.Severity, row.Weight, row.DetectedBy).ShouldBe(("PunchDuringAbsence", "High", (short)60, "Async")),
            () => (row.LedgerSeq, row.DetailJson, row.ActorKind, row.ActorUserId, row.OnBehalfOfUserId).ShouldBe(((long?)null, (string?)null, "System", (UserId?)null, (UserId?)null)),
            () => row.RecordedAtUtc.ShouldBe(new DateTime(2027, 3, 10, 15, 0, 0, DateTimeKind.Utc)));
        row.DetailJson = "{\"absence\":\"SickLeave\"}";

        PunchLedger.PunchSignalAddedBody(row, SignalDetector.Attendance).ToJsonString().ShouldBe(
            $"{{\"punchId\":\"{punch:D}\",\"signal\":\"PunchDuringAbsence\",\"severity\":\"High\",\"detector\":\"Attendance\"}}");

        var synchronous = RiskSignalVocabulary.AsyncRow(punch, row.EmployeeId, RiskSignals.Of(RiskSignalCode.ImpossibleTravel), Guid.CreateVersion7(), row.RecordedAtUtc);
        synchronous.DetectedBy = "Sync";
        Should.Throw<ArgumentException>(() => PunchLedger.PunchSignalAddedBody(synchronous, SignalDetector.Attendance));
    }

    [Fact]
    public void The_command_refuses_a_signal_of_the_punch_path_or_a_severity_outside_its_catalogue()
    {
        var validator = new AddRiskSignalValidator();
        validator.Validate(new AddRiskSignalCommand(Guid.CreateVersion7(), RiskSignals.PunchDuringAbsence(sickLeave: true), SignalDetector.Attendance)).ShouldBeEmpty();
        validator.Validate(new AddRiskSignalCommand(Guid.CreateVersion7(), RiskSignals.Of(RiskSignalCode.NearDuplicate), SignalDetector.Attendance))
            .ShouldHaveSingleItem().FieldErrors!.Keys.ShouldBe(["signalCode"]);

        // OutOfSequence comes only from Attendance, with its severity (part 18e).
        validator.Validate(new AddRiskSignalCommand(Guid.CreateVersion7(), RiskSignals.Of(RiskSignalCode.OutOfSequence), SignalDetector.Attendance)).ShouldBeEmpty();
        validator.Validate(new AddRiskSignalCommand(Guid.CreateVersion7(), RiskSignals.Of(RiskSignalCode.OutOfSequence), SignalDetector.ImpossibleTravel))
            .ShouldHaveSingleItem().FieldErrors!.Keys.ShouldBe(["signalCode"]);
        validator.Validate(new AddRiskSignalCommand(Guid.CreateVersion7(), new RiskSignal(RiskSignalCode.OutOfSequence, Severity.High), SignalDetector.Attendance))
            .ShouldHaveSingleItem().FieldErrors!.Keys.ShouldBe(["signalCode"]);
        validator.Validate(new AddRiskSignalCommand(Guid.CreateVersion7(), new RiskSignal(RiskSignalCode.ImpossibleTravel, Severity.High), SignalDetector.Attendance))
            .ShouldHaveSingleItem().FieldErrors!.Keys.ShouldBe(["signalCode"]);
    }
}
