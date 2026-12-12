using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Shouldly;
using MethodResult = Jornada.Modules.TimeTracking.Punches.MethodResult;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// What the detail and the receipt of a punch read beyond its summary: its signals from <c>time.RiskSignal</c> (BLK-F1-018 part 18a, which replaced the
/// reading of its entry <c>PunchRecorded</c> of part 6f-2), each one with the severity and the weight it was given, and the text of the methods of its receipt
/// (07 <c>PunchReceipt.method</c>).
/// </summary>
public sealed class PunchReadsTests
{
    private static readonly Punch Recorded = new()
    {
        Id = Guid.CreateVersion7(),
        EmployeeId = EmployeeId.From(Guid.CreateVersion7()),
        RecordedAtUtc = new DateTime(2027, 3, 1, 15, 0, 0, 123, DateTimeKind.Utc),
    };

    [Theory]
    [InlineData("NearDuplicate", "Info", 0)]
    [InlineData("LowLocationAccuracy", "Low", 10)]
    [InlineData("OutOfSequence", "Medium", 30)]
    [InlineData("MockLocationDetected", "High", 60)]
    public void A_signal_of_the_punch_path_is_a_row_with_its_name_its_severity_and_its_weight_by_the_system_with_no_entry_of_its_own(
        string name, string level, int weight)
    {
        var (code, severity) = (Enum.Parse<RiskSignalCode>(name), Enum.Parse<Severity>(level));
        var id = Guid.CreateVersion7();

        var row = RiskSignalVocabulary.SyncRow(Recorded, new RiskSignal(code, severity), id);

        (row.Id, row.PunchId, row.EmployeeId, row.RecordedAtUtc).ShouldBe((id, Recorded.Id, Recorded.EmployeeId, Recorded.RecordedAtUtc));
        (row.SignalCode, row.Severity, (int)row.Weight).ShouldBe((name, level, weight), "RN-143: Info 0, Low 10, Medium 30, High 60");
        (row.DetectedBy, row.LedgerSeq, row.DetailJson).ShouldBe(("Sync", (long?)null, (string?)null), "its entry PunchRecorded names it");
        (row.ActorKind, row.ActorUserId, row.OnBehalfOfUserId).ShouldBe(("System", (UserId?)null, (UserId?)null));
        RiskSignalVocabulary.SignalOf(row).ShouldBe(new RiskSignal(code, severity), "the row reads back as the signal it records");
    }

    [Fact]
    public void The_severity_a_row_keeps_is_the_one_of_its_case_not_the_default_of_the_catalogue()
    {
        var row = RiskSignalVocabulary.SyncRow(Recorded, RiskSignals.ForeignSite(allowed: false), Guid.CreateVersion7());

        RiskSignalVocabulary.SignalOf(row).ShouldBe(new RiskSignal(RiskSignalCode.ForeignSite, Severity.Medium), "RN-151: a work site not allowed is Medium");
        row.Weight.ShouldBe((short)30);
    }

    [Theory]
    [InlineData("NotASignal", "Low")]
    [InlineData("nearduplicate", "Info")]
    [InlineData("3", "Low")]
    [InlineData("", "Low")]
    [InlineData("NearDuplicate", "Reject")]
    [InlineData("NearDuplicate", "medium")]
    [InlineData("NearDuplicate", "2")]
    public void A_row_with_a_name_or_a_severity_outside_its_check_constraint_is_an_inconsistency(string code, string severity) =>
        Should.Throw<InvalidOperationException>(() => RiskSignalVocabulary.SignalOf(new PunchRiskSignal { SignalCode = code, Severity = severity }));

    [Fact]
    public void The_check_constraint_of_the_names_is_the_catalogue_of_06_and_nothing_else()
    {
        RiskSignalVocabulary.Codes.ShouldBe(Enum.GetNames<RiskSignalCode>(), ignoreOrder: true, "D35: every name of the catalogue, none more");
        RiskSignalVocabulary.Codes.Count.ShouldBe(34, "06 §3.6.1 lists 34 names, the three of phase 2 among them");
        RiskSignalVocabulary.CodeCheck.ShouldBe($"[SignalCode] IN ({string.Join(", ", RiskSignals.Catalogue.Select(static entry => $"'{entry.Code}'"))})");
        RiskSignalVocabulary.SeverityCheck.ShouldBe("[Severity] IN ('Info', 'Low', 'Medium', 'High')");
        RiskSignalVocabulary.DetectionCheck.ShouldBe("[DetectedBy] IN ('Sync', 'Async')");
    }

    [Fact]
    public void The_method_of_a_receipt_names_the_methods_of_the_rule_in_spanish_or_the_channel_without_them()
    {
        ReceiptMethod.Of([new MethodResult("Geofence", "Pass"), new MethodResult("SelfieEvidence", "Pending")], "App").ShouldBe("Geocerca + foto");
        ReceiptMethod.Of([new MethodResult("WebIp", "Indeterminate")], "Web").ShouldBe("Red autorizada");
        ReceiptMethod.Of([new MethodResult("RotatingQr", "Pass")], "App").ShouldBe("QR del centro");
        ReceiptMethod.Of([], "Web").ShouldBe("Web");
        ReceiptMethod.Of([], "Kiosk").ShouldBe("Kiosco");
        Should.Throw<InvalidOperationException>(() => ReceiptMethod.Of([new MethodResult("Telepathy", "Pass")], "Web"));
        Should.Throw<InvalidOperationException>(() => ReceiptMethod.Of([], "Fax"));
    }
}
